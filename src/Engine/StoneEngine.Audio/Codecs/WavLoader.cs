using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Media;
using System;
using System.IO;

namespace StoneEngine.Audio.Codecs
{
    /// <summary>
    /// WAV 格式编解码器。使用 MonoGame 原生 SoundEffect.FromStream 解码。
    /// </summary>
    public class WavLoader : IAudioCodec
    {
        /// <summary>是否支持 ".wav" 扩展名。</summary>
        /// <param name="fileExtension">文件扩展名。</param>
        /// <returns>支持返回 true。</returns>
        public bool Supports(string fileExtension)
        {
            return string.Equals(fileExtension, ".wav", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>用 <see cref="SoundEffect.FromStream"/> 解码 WAV 为音效。</summary>
        /// <param name="path">文件路径。</param>
        /// <returns>音效。</returns>
        public SoundEffect LoadSoundEffect(string path)
        {
            using var stream = File.OpenRead(path);
            return SoundEffect.FromStream(stream);
        }

        /// <summary>加载为 <see cref="Song"/>（走 MediaPlayer 流式播放）。</summary>
        /// <param name="path">文件路径。</param>
        /// <returns>音乐对象。</returns>
        public Song LoadSong(string path)
        {
            var uri = new Uri(Path.GetFullPath(path));
            return Song.FromUri(Path.GetFileNameWithoutExtension(path), uri);
        }

        /// <summary>WAV 走 Song/MediaPlayer 路径，不支持流式，返回 null。</summary>
        /// <param name="path">文件路径。</param>
        /// <returns>恒为 null。</returns>
        public DynamicSoundEffectInstance CreateStream(string path)
        {
            // WAV 走 Song/MediaPlayer 路径，不需要流式
            return null;
        }
    }
}
