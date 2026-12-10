using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Media;
using System;

namespace StoneEngine.Audio
{
    /// <summary>
    /// 音乐剪辑，包装 Song（WAV/MP3 走 MediaPlayer）或 DynamicSoundEffectInstance（OGG 流式）。
    /// </summary>
    public sealed class MusicClip : IDisposable
    {
        private Song _song;
        private DynamicSoundEffectInstance _stream;
        private bool _disposed;

        /// <summary>
        /// 剪辑名称。
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// 底层 Song 对象（WAV/MP3 路径）。
        /// </summary>
        public Song Song => _song;

        /// <summary>
        /// 流式 DynamicSoundEffectInstance（OGG 路径）。
        /// </summary>
        public DynamicSoundEffectInstance Stream => _stream;

        /// <summary>
        /// 是否为流式播放（OGG）。
        /// </summary>
        public bool IsStreaming => _stream != null;

        /// <summary>
        /// 是否已释放。
        /// </summary>
        public bool IsDisposed => _disposed;

        private MusicClip(string name)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
        }

        /// <summary>从文件加载音乐。自动识别 WAV/MP3/OGG 格式：WAV/MP3 走 Song + MediaPlayer；OGG 走流式。</summary>
        /// <param name="name">剪辑名称。</param>
        /// <param name="path">音频文件路径。</param>
        /// <returns>音乐剪辑。</returns>
        public static MusicClip Load(string name, string path)
        {
            var clip = new MusicClip(name);

            if (AudioFormatLoader.RequiresStream(path))
            {
                // OGG → 流式
                clip._stream = AudioFormatLoader.CreateStream(path);
            }
            else
            {
                // WAV/MP3 → Song
                clip._song = AudioFormatLoader.LoadSong(path);
            }

            return clip;
        }

        /// <summary>从 MonoGame Content Pipeline 加载音乐（.xnb 格式的 Song）。</summary>
        /// <param name="name">剪辑名称。</param>
        /// <param name="contentName">Content 资源名（不含扩展名）。</param>
        /// <returns>音乐剪辑。</returns>
        public static MusicClip FromContent(string name, string contentName)
        {
            var clip = new MusicClip(name);
            clip._song = EngineGame.Instance.Content.Load<Song>(contentName);
            return clip;
        }

        /// <summary>释放底层 Song/流式实例。</summary>
        public void Dispose()
        {
            if (!_disposed)
            {
                _stream?.Dispose();
                _song?.Dispose();
                _stream = null;
                _song = null;
                _disposed = true;
            }
        }

        public override string ToString() => $"MusicClip[{Name}, {(IsStreaming ? "Stream" : "Song")}]";
    }
}
