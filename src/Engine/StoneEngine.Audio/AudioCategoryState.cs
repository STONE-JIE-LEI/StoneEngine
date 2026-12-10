using StoneEngine.Core;
using System;

namespace StoneEngine.Audio
{
    /// <summary>
    /// 音频分类状态。管理每个分类的音量和静音状态，
    /// 计算有效音量（用户音量 × 分类音量 × Master 音量）。
    /// </summary>
    public sealed class AudioCategoryState
    {
        private float _volume = 1f;
        private bool _muted = false;

        /// <summary>
        /// 所属分类名称。
        /// </summary>
        public AudioCategoryName Category { get; }

        /// <summary>
        /// 分类音量 [0, 1]。默认 1.0。
        /// </summary>
        public float Volume
        {
            get => _volume;
            set
            {
                float clamped = Math.Clamp(value, 0f, 1f);
                if (Math.Abs(_volume - clamped) < 0.0001f) return;
                _volume = clamped;
                VolumeChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>
        /// 是否静音。
        /// </summary>
        public bool Muted
        {
            get => _muted;
            set
            {
                if (_muted == value) return;
                _muted = value;
                VolumeChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>
        /// 该分类的有效音量（考虑静音后为 0）。
        /// 注意：Master 分类本身不需要再乘 Master 音量。
        /// </summary>
        public float EffectiveVolume => _muted ? 0f : _volume;

        /// <summary>
        /// 音量或静音状态变化时触发。
        /// </summary>
        public event EventHandler VolumeChanged;

        /// <summary>构造分类状态（默认音量 1.0）。</summary>
        /// <param name="category">分类名。</param>
        public AudioCategoryState(AudioCategoryName category)
        {
            Category = category;
        }

        /// <summary>构造分类状态并指定初始音量。</summary>
        /// <param name="category">分类名。</param>
        /// <param name="volume">初始音量（0~1，自动钳制）。</param>
        public AudioCategoryState(AudioCategoryName category, float volume) : this(category)
        {
            _volume = Math.Clamp(volume, 0f, 1f);
        }
    }
}
