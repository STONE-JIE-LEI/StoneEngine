using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Media;
using StoneEngine.Audio.Codecs;
using System;
using System.Collections.Generic;
using System.IO;

namespace StoneEngine.Audio
{
    /// <summary>
    /// 统一音频格式加载入口。按文件扩展名分派到具体编解码器。
    /// 内置支持 WAV、MP3、OGG 三种格式。用户可通过 RegisterCodec 扩展更多格式。
    /// </summary>
    public static class AudioFormatLoader
    {
        private static readonly List<IAudioCodec> _codecs = new()
        {
            new WavLoader(),
            new Mp3Loader(),
            new OggLoader()
        };

        /// <summary>注册自定义编解码器，扩展音频格式支持。</summary>
        /// <param name="codec">编解码器实现。</param>
        public static void RegisterCodec(IAudioCodec codec)
        {
            if (codec == null) throw new ArgumentNullException(nameof(codec));
            _codecs.Add(codec);
        }

        /// <summary>根据文件扩展名查找匹配的编解码器；无匹配抛 <see cref="NotSupportedException"/>。</summary>
        /// <param name="path">音频文件路径。</param>
        /// <returns>匹配的编解码器。</returns>
        public static IAudioCodec FindCodec(string path)
        {
            string ext = Path.GetExtension(path);
            foreach (var codec in _codecs)
            {
                if (codec.Supports(ext))
                    return codec;
            }
            throw new NotSupportedException($"不支持的音频格式: {ext}（路径: {path}）。支持的格式: .wav, .mp3, .ogg");
        }

        /// <summary>加载音频文件为 <see cref="SoundEffect"/>（用于短 SFX；支持 WAV/MP3/OGG）。</summary>
        /// <param name="path">音频文件路径。</param>
        /// <returns>音效。</returns>
        public static SoundEffect LoadSoundEffect(string path)
        {
            var codec = FindCodec(path);
            return codec.LoadSoundEffect(path);
        }

        /// <summary>加载音频文件为 <see cref="Song"/>（WAV/MP3 走 MediaPlayer；OGG 返回 null，应改用 <see cref="CreateStream"/>）。</summary>
        /// <param name="path">音频文件路径。</param>
        /// <returns>音乐对象或 null。</returns>
        public static Song LoadSong(string path)
        {
            var codec = FindCodec(path);
            return codec.LoadSong(path);
        }

        /// <summary>创建流式 <see cref="DynamicSoundEffectInstance"/>（OGG；WAV/MP3 返回 null，应改用 <see cref="LoadSong"/>）。</summary>
        /// <param name="path">音频文件路径。</param>
        /// <returns>流式实例或 null。</returns>
        public static DynamicSoundEffectInstance CreateStream(string path)
        {
            var codec = FindCodec(path);
            return codec.CreateStream(path);
        }

        /// <summary>判断指定格式是否支持 Song 路径（非流式）。</summary>
        /// <param name="path">音频文件路径。</param>
        /// <returns>支持返回 true。</returns>
        public static bool SupportsSong(string path)
        {
            var codec = FindCodec(path);
            return codec.LoadSong(path) != null || codec is Codecs.WavLoader || codec is Codecs.Mp3Loader;
        }

        /// <summary>判断指定格式是否需要流式播放路径（当前仅 .ogg）。</summary>
        /// <param name="path">音频文件路径。</param>
        /// <returns>需要流式返回 true。</returns>
        public static bool RequiresStream(string path)
        {
            string ext = Path.GetExtension(path);
            return string.Equals(ext, ".ogg", StringComparison.OrdinalIgnoreCase);
        }
    }
}
