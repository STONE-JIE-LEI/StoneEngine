using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Media;
using System;

namespace StoneEngine.Audio.Codecs
{
    /// <summary>
    /// 音频编解码器接口。新增音频格式只需实现此接口并注册到 AudioFormatLoader。
    /// </summary>
    public interface IAudioCodec
    {
        /// <summary>是否支持指定的文件扩展名（如 ".wav"、".mp3"、".ogg"）。</summary>
        /// <param name="fileExtension">文件扩展名（含点）。</param>
        /// <returns>支持返回 true。</returns>
        bool Supports(string fileExtension);

        /// <summary>加载为 <see cref="SoundEffect"/>（用于短 SFX，全量解码到内存）。</summary>
        /// <param name="path">音频文件路径。</param>
        /// <returns>解码后的音效。</returns>
        SoundEffect LoadSoundEffect(string path);

        /// <summary>加载为 <see cref="Song"/>（用于流式音乐，WAV/MP3 走 MediaPlayer）；返回 null 表示该格式不支持 Song 路径（如 OGG）。</summary>
        /// <param name="path">音频文件路径。</param>
        /// <returns>音乐对象或 null。</returns>
        Song LoadSong(string path);

        /// <summary>创建流式 <see cref="DynamicSoundEffectInstance"/>（用于 OGG 流式音乐）；返回 null 表示该格式不支持流式路径。</summary>
        /// <param name="path">音频文件路径。</param>
        /// <returns>流式实例或 null。</returns>
        DynamicSoundEffectInstance CreateStream(string path);
    }
}
