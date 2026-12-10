using Microsoft.Xna.Framework.Audio;
using System;

namespace StoneEngine.Audio
{
    /// <summary>
    /// 音频剪辑，包装 SoundEffect 用于短音效播放。
    /// 支持 WAV、MP3、OGG 格式加载（通过 AudioFormatLoader 自动选择编解码器）。
    /// </summary>
    public sealed class AudioClip : IDisposable
    {
        private SoundEffect _effect;
        private bool _disposed;

        /// <summary>
        /// 剪辑名称，用于在 AudioSystem 中注册和查找。
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// 底层 MonoGame SoundEffect 对象。
        /// </summary>
        public SoundEffect Effect => _effect;

        /// <summary>
        /// 剪辑时长（秒）。
        /// </summary>
        public float Duration => _effect?.Duration.Seconds ?? 0f;

        /// <summary>
        /// 是否已释放。
        /// </summary>
        public bool IsDisposed => _disposed;

        internal AudioClip(string name, SoundEffect effect)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            _effect = effect ?? throw new ArgumentNullException(nameof(effect));
        }

        /// <summary>
        /// 创建 SoundEffectInstance 用于播放控制（由 SoundChannel 调用）。
        /// </summary>
        internal SoundEffectInstance CreateInstance()
        {
            if (_disposed || _effect == null)
                throw new ObjectDisposedException(nameof(AudioClip));
            return _effect.CreateInstance();
        }

        /// <summary>
        /// 从文件加载音频剪辑。自动识别 WAV/MP3/OGG 格式。
        /// </summary>
        /// <param name="name">剪辑名称</param>
        /// <param name="path">文件路径</param>
        public static AudioClip FromFile(string name, string path)
        {
            var effect = AudioFormatLoader.LoadSoundEffect(path);
            return new AudioClip(name, effect);
        }

        /// <summary>
        /// 从字节数据加载音频剪辑（WAV/MP3 格式）。
        /// </summary>
        public static AudioClip FromBytes(string name, byte[] data)
        {
            using var stream = new System.IO.MemoryStream(data);
            var effect = SoundEffect.FromStream(stream);
            return new AudioClip(name, effect);
        }

        /// <summary>
        /// 从 MonoGame Content Pipeline 加载（.xnb 格式的 SoundEffect）。
        /// </summary>
        public static AudioClip FromContent(string name, string contentName)
        {
            var effect = EngineGame.Instance.Content.Load<SoundEffect>(contentName);
            return new AudioClip(name, effect);
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _effect?.Dispose();
                _effect = null;
                _disposed = true;
            }
        }

        public override string ToString() => $"AudioClip[{Name}, {Duration:F1}s]";
    }
}
