using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Media;
using NVorbis;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;

namespace StoneEngine.Audio.Codecs
{
    /// <summary>
    /// OGG 格式编解码器。使用 NVorbis 解码 OGG Vorbis 音频。
    /// SFX：全量解码为 16-bit PCM → SoundEffect 构造函数。
    /// 音乐：后台线程流式解码 → DynamicSoundEffectInstance.SubmitBuffer。
    /// </summary>
    public class OggLoader : IAudioCodec
    {
        /// <summary>是否支持 ".ogg" 扩展名。</summary>
        /// <param name="fileExtension">文件扩展名。</param>
        /// <returns>支持返回 true。</returns>
        public bool Supports(string fileExtension)
        {
            return string.Equals(fileExtension, ".ogg", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>全量解码 OGG → 16-bit PCM → <see cref="SoundEffect"/>（用于 SFX）。</summary>
        /// <param name="path">文件路径。</param>
        /// <returns>音效。</returns>
        public SoundEffect LoadSoundEffect(string path)
        {
            // 全量解码 OGG → 16-bit PCM → SoundEffect
            using var reader = new VorbisReader(path);

            // SoundEffect 只支持 8-bit 或 16-bit PCM
            // 我们使用 16-bit PCM
            int sampleRate = reader.SampleRate;
            AudioChannels channels = reader.Channels == 1 ? AudioChannels.Mono : AudioChannels.Stereo;

            // 估算总样本数（可能不准确，用 List 动态增长）
            // 每秒 sampleRate * channels 个 float 样本
            int estimatedSamples = (int)(reader.TotalTime.TotalSeconds * sampleRate * reader.Channels);
            // 预分配估计大小的 1.5 倍，避免频繁扩容
            var floatBuffer = new float[Math.Max(estimatedSamples, sampleRate * reader.Channels) * 3 / 2];
            int totalFloatsRead = 0;

            int read;
            do
            {
                int remaining = floatBuffer.Length - totalFloatsRead;
                if (remaining < sampleRate * reader.Channels)
                {
                    // 扩容
                    int newSize = floatBuffer.Length * 2;
                    var newBuffer = new float[newSize];
                    Array.Copy(floatBuffer, newBuffer, totalFloatsRead);
                    floatBuffer = newBuffer;
                    remaining = newSize - totalFloatsRead;
                }

                read = reader.ReadSamples(floatBuffer, totalFloatsRead, remaining);
                totalFloatsRead += read;
            } while (read > 0);

            // 转换 float [-1, 1] → 16-bit PCM [-32768, 32767]
            int byteCount = totalFloatsRead * 2; // 每个 sample 2 字节
            byte[] pcmBuffer = new byte[byteCount];
            for (int i = 0; i < totalFloatsRead; i++)
            {
                float sample = Math.Clamp(floatBuffer[i], -1f, 1f);
                short pcmValue = (short)(sample * 32767f);
                // 小端序
                pcmBuffer[i * 2] = (byte)(pcmValue & 0xFF);
                pcmBuffer[i * 2 + 1] = (byte)((pcmValue >> 8) & 0xFF);
            }

            return new SoundEffect(pcmBuffer, sampleRate, channels);
        }

        /// <summary>OGG 不支持 Song 路径（MediaPlayer 无法播放 OGG），返回 null。</summary>
        /// <param name="path">文件路径。</param>
        /// <returns>恒为 null。</returns>
        public Song LoadSong(string path)
        {
            // OGG 不支持 Song 路径（MediaPlayer 无法播放 OGG）
            return null;
        }

        /// <summary>创建流式 <see cref="DynamicSoundEffectInstance"/>（后台线程 NVorbis 解码 + BufferNeeded 提交）。</summary>
        /// <param name="path">文件路径。</param>
        /// <returns>流式实例。</returns>
        public DynamicSoundEffectInstance CreateStream(string path)
        {
            using var reader = new VorbisReader(path);
            int sampleRate = reader.SampleRate;
            AudioChannels channels = reader.Channels == 1 ? AudioChannels.Mono : AudioChannels.Stereo;

            var stream = new DynamicSoundEffectInstance(sampleRate, channels);
            var feeder = new OggStreamFeeder(path, stream, sampleRate, reader.Channels);
            feeder.Start();

            return stream;
        }
    }

    /// <summary>
    /// OGG 流式喂料器：后台线程持续解码 OGG → 填充 DynamicSoundEffectInstance 缓冲区。
    /// 线程安全：仅操作缓冲队列，不直接调用 MonoGame API（SubmitBuffer 在主线程通过 BufferNeeded 事件触发）。
    /// </summary>
    internal sealed class OggStreamFeeder
    {
        private readonly string _path;
        private readonly DynamicSoundEffectInstance _stream;
        private readonly int _sampleRate;
        private readonly int _channels;
        private readonly Thread _thread;
        private volatile bool _running;
        private readonly ConcurrentQueue<byte[]> _bufferQueue = new();
        private const int MaxQueuedBuffers = 8;       // 限制内存占用
        private const int BufferDurationMs = 500;      // 每个缓冲块的时长

        /// <summary>构造喂料器（创建后台解码线程，未启动）。</summary>
        /// <param name="path">OGG 文件路径。</param>
        /// <param name="stream">目标流式实例。</param>
        /// <param name="sampleRate">采样率。</param>
        /// <param name="channels">声道数。</param>
        public OggStreamFeeder(string path, DynamicSoundEffectInstance stream, int sampleRate, int channels)
        {
            _path = path;
            _stream = stream;
            _sampleRate = sampleRate;
            _channels = channels;
            _thread = new Thread(DecodeLoop)
            {
                IsBackground = true,
                Name = $"OggStream_{Path.GetFileNameWithoutExtension(path)}"
            };
        }

        /// <summary>启动：订阅 BufferNeeded 并启动后台解码线程。</summary>
        public void Start()
        {
            _running = true;
            _stream.BufferNeeded += OnBufferNeeded;
            _thread.Start();
        }

        /// <summary>停止：退订事件并清空缓冲队列。</summary>
        public void Stop()
        {
            _running = false;
            _stream.BufferNeeded -= OnBufferNeeded;
            // 清空队列
            while (_bufferQueue.TryDequeue(out _)) { }
        }

        private void OnBufferNeeded(object sender, EventArgs e)
        {
            // 主线程回调：从队列取一个缓冲块提交
            if (_bufferQueue.TryDequeue(out var buffer))
            {
                try
                {
                    _stream.SubmitBuffer(buffer, 0, buffer.Length);
                }
                catch (ObjectDisposedException)
                {
                    _running = false;
                }
            }
        }

        private void DecodeLoop()
        {
            try
            {
                using var reader = new VorbisReader(_path);

                // 每个缓冲块的 float 样本数
                int floatsPerBuffer = _sampleRate * _channels * BufferDurationMs / 1000;
                // 每个缓冲块的字节数（16-bit PCM）
                int bytesPerBuffer = floatsPerBuffer * 2;
                float[] floatBuffer = new float[floatsPerBuffer];

                while (_running)
                {
                    // 控制队列大小，避免内存膨胀
                    while (_bufferQueue.Count >= MaxQueuedBuffers && _running)
                    {
                        Thread.Sleep(20);
                    }

                    if (!_running) break;

                    int read = reader.ReadSamples(floatBuffer, 0, floatsPerBuffer);
                    if (read == 0)
                    {
                        // 解码完毕，循环播放则重新开始
                        reader.TimePosition = TimeSpan.Zero;
                        continue;
                    }

                    // 转换为 16-bit PCM
                    byte[] pcmBuffer = new byte[read * 2];
                    for (int i = 0; i < read; i++)
                    {
                        float sample = Math.Clamp(floatBuffer[i], -1f, 1f);
                        short pcmValue = (short)(sample * 32767f);
                        pcmBuffer[i * 2] = (byte)(pcmValue & 0xFF);
                        pcmBuffer[i * 2 + 1] = (byte)((pcmValue >> 8) & 0xFF);
                    }

                    _bufferQueue.Enqueue(pcmBuffer);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[OggStreamFeeder] 解码线程异常: {ex.Message}");
            }
        }
    }
}
