using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using StoneEngine.Core;
using System;

namespace StoneEngine.Audio
{
    /// <summary>
    /// 活动声音句柄，包装 SoundEffectInstance 提供播放控制、分类音量合成和淡入淡出。
    /// 对象由 AudioSystem 池化管理，不应被用户长期持有。
    /// </summary>
    public sealed class SoundChannel
    {
        private SoundEffectInstance _instance;
        private AudioCategoryName _category;
        private float _userVolume = 1f;
        private float _userPitch = 0f;
        private float _userPan = 0f;
        private float _fadeValue = 1f;
        private float _fadeTarget = 1f;
        private float _fadeRate = 0f;
        private bool _fadeStopAfter = false;
        private float _spatialFactor = 1f;  // 3D 距离衰减因子（非 3D 时为 1）

        // 3D 空间音频字段
        private bool _is3D;
        private Vector2 _worldPos;
        private float _minDistance = 100f;
        private float _maxDistance = 1000f;
        private float _panRange = 960f; // 约屏幕半宽

        /// <summary>
        /// 所属分类。
        /// </summary>
        public AudioCategoryName Category
        {
            get => _category;
            set
            {
                if (Enum.IsDefined(typeof(AudioCategoryName), value)) _category = value;
            }
        }

        /// <summary>
        /// 是否正在播放。
        /// </summary>
        public bool IsPlaying => _instance?.State == SoundState.Playing;

        /// <summary>
        /// 是否已暂停。
        /// </summary>
        public bool IsPaused => _instance?.State == SoundState.Paused;

        /// <summary>
        /// 是否已停止（可回收）。
        /// </summary>
        public bool IsStopped => _instance == null || _instance.State == SoundState.Stopped;

        /// <summary>
        /// 是否循环播放。
        /// </summary>
        public bool IsLooping => _instance?.IsLooped ?? false;

        /// <summary>
        /// 用户设置的音量 [0, 1]。
        /// </summary>
        public float Volume
        {
            get => _userVolume;
            set => _userVolume = Math.Clamp(value, 0f, 1f);
        }

        /// <summary>
        /// 用户设置的音高 [-1, 1]。
        /// </summary>
        public float Pitch
        {
            get => _userPitch;
            set => _userPitch = Math.Clamp(value, -1f, 1f);
        }

        /// <summary>
        /// 用户设置的声像 [-1, 1]。3D 模式下会被空间计算覆盖。
        /// </summary>
        public float Pan
        {
            get => _userPan;
            set => _userPan = Math.Clamp(value, -1f, 1f);
        }

        /// <summary>
        /// 是否启用 3D 空间音频。
        /// </summary>
        public bool Is3D
        {
            get => _is3D;
            set => _is3D = value;
        }

        /// <summary>
        /// 3D 世界坐标位置。
        /// </summary>
        public Vector2 WorldPos
        {
            get => _worldPos;
            set => _worldPos = value;
        }

        /// <summary>
        /// 3D 最小距离（此距离内音量不衰减）。
        /// </summary>
        public float MinDistance
        {
            get => _minDistance;
            set => _minDistance = Math.Max(0f, value);
        }

        /// <summary>
        /// 3D 最大距离（此距离外音量为 0）。
        /// </summary>
        public float MaxDistance
        {
            get => _maxDistance;
            set => _maxDistance = Math.Max(_minDistance, value);
        }

        /// <summary>
        /// 3D 声像计算范围（世界单位）。约屏幕半宽。
        /// </summary>
        public float PanRange
        {
            get => _panRange;
            set => _panRange = Math.Max(1f, value);
        }

        /// <summary>
        /// 底层 SoundEffectInstance（内部使用）。
        /// </summary>
        internal SoundEffectInstance Instance => _instance;

        /// <summary>该声道当前是否仍绑定着指定实例（用于外部流式音频在声道池回收后安全解耦）。</summary>
        public bool IsBoundTo(SoundEffectInstance instance)
            => _instance != null && ReferenceEquals(_instance, instance);

        /// <summary>
        /// 绑定 SoundEffectInstance 并重置状态（由 AudioSystem 池化调用）。
        /// </summary>
        internal void Bind(SoundEffectInstance instance, AudioCategoryName category)
        {
            _instance = instance;
            _category = category;
            _userVolume = 1f;
            _userPitch = 0f;
            _userPan = 0f;
            _fadeValue = 1f;
            _fadeTarget = 1f;
            _fadeRate = 0f;
            _fadeStopAfter = false;
            _spatialFactor = 1f;
            _is3D = false;
            _worldPos = Vector2.Zero;
        }

        /// <summary>
        /// 解绑 SoundEffectInstance（回收时调用）。
        /// </summary>
        internal SoundEffectInstance Unbind()
        {
            var inst = _instance;
            _instance = null;
            return inst;
        }

        /// <summary>
        /// 开始播放。
        /// </summary>
        public void Play()
        {
            _instance?.Play();
        }

        /// <summary>
        /// 停止播放。
        /// </summary>
        public void Stop()
        {
            _instance?.Stop(true);
        }

        /// <summary>
        /// 暂停播放。
        /// </summary>
        public void Pause()
        {
            _instance?.Pause();
        }

        /// <summary>
        /// 恢复播放。
        /// </summary>
        public void Resume()
        {
            _instance?.Resume();
        }

        /// <summary>
        /// 开始淡入。
        /// </summary>
        /// <param name="seconds">淡入时长（秒）</param>
        /// <param name="targetVolume">目标音量</param>
        public void FadeIn(float seconds, float targetVolume = 1f)
        {
            _fadeValue = 0f;
            _fadeTarget = Math.Clamp(targetVolume, 0f, 1f);
            _fadeRate = seconds > 0f ? 1f / seconds : float.MaxValue;
            _fadeStopAfter = false;
        }

        /// <summary>
        /// 开始淡出。
        /// </summary>
        /// <param name="seconds">淡出时长（秒）</param>
        /// <param name="stopAfter">淡出完毕后是否停止播放</param>
        public void FadeOut(float seconds, bool stopAfter = true)
        {
            _fadeTarget = 0f;
            _fadeRate = seconds > 0f ? 1f / seconds : float.MaxValue;
            _fadeStopAfter = stopAfter;
        }

        /// <summary>
        /// 推进淡变（每帧由 AudioSystem.Update 调用）。
        /// </summary>
        internal void UpdateFade(float deltaTime)
        {
            if (_fadeRate <= 0f) return;

            if (_fadeValue < _fadeTarget)
            {
                _fadeValue += _fadeRate * deltaTime;
                if (_fadeValue >= _fadeTarget)
                {
                    _fadeValue = _fadeTarget;
                    _fadeRate = 0f;
                }
            }
            else if (_fadeValue > _fadeTarget)
            {
                _fadeValue -= _fadeRate * deltaTime;
                if (_fadeValue <= _fadeTarget)
                {
                    _fadeValue = _fadeTarget;
                    _fadeRate = 0f;
                    if (_fadeStopAfter)
                    {
                        Stop();
                    }
                }
            }
        }

        /// <summary>
        /// 应用 2D 空间音频计算（距离衰减 + 声像）。
        /// 计算 _spatialFactor 和覆盖 _userPan。
        /// </summary>
        internal void Apply2D(in Vector2 listenerPos, in Vector2 listenerForward)
        {
            if (!_is3D || _instance == null)
            {
                _spatialFactor = 1f;
                return;
            }

            float dx = _worldPos.X - listenerPos.X;
            float dy = _worldPos.Y - listenerPos.Y;
            float distance = (float)Math.Sqrt(dx * dx + dy * dy);

            // 线性距离衰减
            if (distance <= _minDistance)
                _spatialFactor = 1f;
            else if (distance >= _maxDistance)
                _spatialFactor = 0f;
            else
                _spatialFactor = 1f - (distance - _minDistance) / (_maxDistance - _minDistance);

            // 声像计算：基于 emitter 相对 listener 的 X 偏移
            _userPan = _panRange > 0f ? Math.Clamp(dx / _panRange, -1f, 1f) : 0f;
        }

        /// <summary>
        /// 应用分类音量合成（用户音量 × 分类音量 × Master 音量 × 淡变值 × 空间衰减）。
        /// </summary>
        internal void ApplyCategoryVolume(float categoryVolume, float masterVolume)
        {
            if (_instance == null) return;

            float finalVolume = Math.Clamp(
                _userVolume * categoryVolume * masterVolume * _fadeValue * _spatialFactor,
                0f, 1f);

            _instance.Volume = finalVolume;
            _instance.Pitch = _userPitch;
            _instance.Pan = _userPan;
        }
    }
}
