using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Media;
using SharpDX.MediaFoundation;
using System;
using System.IO;
using System.Runtime.InteropServices;

namespace StoneEngine.Audio.Codecs
{
    /// <summary>
    /// MP3 格式编解码器。
    /// <para>
    /// SFX：<b>用 Media Foundation SourceReader 解码成 PCM</b> 再交给 <see cref="SoundEffect"/>。
    /// 不能直接用 <c>SoundEffect.FromStream</c> —— 它只接受 PCM/IEEE Float WAV，喂 MP3 会抛
    /// “Ensure that the specified stream contains valid PCM or IEEE Float wave data”。
    /// </para>
    /// <para>音乐：仍走 <see cref="Song.FromUri"/> + MediaPlayer。</para>
    /// </summary>
    public class Mp3Loader : IAudioCodec
    {
        /// <summary>是否支持 ".mp3" 扩展名。</summary>
        /// <param name="fileExtension">文件扩展名。</param>
        /// <returns>支持返回 true。</returns>
        public bool Supports(string fileExtension)
        {
            return string.Equals(fileExtension, ".mp3", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Media Foundation 解码 MP3 → 16-bit PCM → <see cref="SoundEffect"/>（用于 SFX）。</summary>
        /// <param name="path">文件路径。</param>
        /// <returns>音效。</returns>
        public SoundEffect LoadSoundEffect(string path)
        {
            try
            {
                using var decoder = new AudioDecoder();
                using var stream = File.OpenRead(path);
                decoder.SetSourceStream(stream);

                var format = decoder.WaveFormat;
                using var pcm = new MemoryStream();
                foreach (var sample in decoder.GetSamples())
                {
                    if (sample.Size <= 0) continue;
                    var buffer = new byte[sample.Size];
                    Marshal.Copy(sample.Pointer, buffer, 0, buffer.Length);
                    pcm.Write(buffer, 0, buffer.Length);
                }

                if (pcm.Length == 0)
                    throw new InvalidOperationException("Media Foundation 未输出任何 PCM 数据");

                AudioChannels channels = format.Channels == 1 ? AudioChannels.Mono : AudioChannels.Stereo;
                return new SoundEffect(pcm.ToArray(), format.SampleRate, channels);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"MP3 解码失败《{Path.GetFileName(path)}》：{ex.Message}" +
                    "（需要 Windows Media Foundation 解码器；也可转成 WAV/OGG）", ex);
            }
        }

        /// <summary>加载为 <see cref="Song"/>（走 MediaPlayer 流式播放）。</summary>
        /// <param name="path">文件路径。</param>
        /// <returns>音乐对象。</returns>
        public Song LoadSong(string path)
        {
            var uri = new Uri(Path.GetFullPath(path));
            return Song.FromUri(Path.GetFileNameWithoutExtension(path), uri);
        }

        /// <summary>MP3 走 Song/MediaPlayer 路径，不支持流式，返回 null。</summary>
        /// <param name="path">文件路径。</param>
        /// <returns>恒为 null。</returns>
        public DynamicSoundEffectInstance CreateStream(string path)
        {
            // MP3 走 Song/MediaPlayer 路径，不需要流式
            return null;
        }
    }
}
