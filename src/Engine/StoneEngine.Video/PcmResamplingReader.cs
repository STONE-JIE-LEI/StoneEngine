using System;

namespace StoneEngine.Video
{
    /// <summary>
    /// 对 48 kHz / 立体声 / S16LE PCM 做按播放速率消费的流式读取器。
    /// <para>
    /// 输出采样率固定为 48 kHz（与 <c>DynamicSoundEffectInstance</c> 输出一致），但每输出一帧只向前消费
    /// <see cref="PlaybackRate"/> 个源帧，从而支持任意正速率（不局限于 XAudio2 Pitch 的 0.5–2×）：
    /// 速率 1 时直接切片零重采样；其他速率用线性插值连续读取，游标跨缓冲保持小数帧位置。
    /// 由更新链传入的游戏时间缩放与 <c>PlaybackSpeed</c> 相乘后作为本读取器的速率。
    /// </para>
    /// </summary>
    internal sealed class PcmResamplingReader
    {
        internal const int OutputSampleRate = FFmpegAudioDecoder.OutputSampleRate;
        internal const int BytesPerFrame = FFmpegAudioDecoder.BytesPerFrame;

        private readonly byte[] _pcm;
        private readonly int _sourceFrameCount;
        private double _sourceFrame;

        public double PlaybackRate { get; }
        public double SourceFrame => _sourceFrame;
        public double SourceSeconds => _sourceFrame / OutputSampleRate;

        public bool HasMore => PlaybackRate > 0.0 && _sourceFrame < _sourceFrameCount - 1e-9;

        public PcmResamplingReader(byte[] pcm, double startSeconds, double playbackRate)
        {
            if (pcm == null) throw new ArgumentNullException(nameof(pcm));
            if (double.IsNaN(playbackRate) || playbackRate <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(playbackRate), "播放速率必须为正数。");

            _pcm = pcm;
            _sourceFrameCount = pcm.Length / BytesPerFrame;
            PlaybackRate = playbackRate;
            double startFrame = double.IsFinite(startSeconds) ? Math.Max(0.0, startSeconds) * OutputSampleRate : 0.0;
            _sourceFrame = Math.Min(startFrame, _sourceFrameCount);
        }

        /// <summary>
        /// 读取至多 <paramref name="maxOutputFrames"/> 个输出帧（每帧 4 字节）。返回一块新的连续 PCM 缓冲；
        /// 到尾部返回 null。
        /// </summary>
        public byte[]? ReadChunk(int maxOutputFrames)
        {
            if (maxOutputFrames <= 0 || !HasMore) return null;

            double remainingSource = _sourceFrameCount - _sourceFrame;
            long remainingOutput = (long)Math.Ceiling(remainingSource / PlaybackRate - 1e-9);
            int frames = (int)Math.Min(maxOutputFrames, Math.Max(0L, remainingOutput));
            if (frames <= 0) return null;

            if (Math.Abs(PlaybackRate - 1.0) < 1e-9)
            {
                int start = (int)Math.Floor(_sourceFrame + 1e-9);
                int copyFrames = Math.Min(frames, _sourceFrameCount - start);
                if (copyFrames <= 0) return null;
                byte[] exact = new byte[copyFrames * BytesPerFrame];
                Buffer.BlockCopy(_pcm, start * BytesPerFrame, exact, 0, exact.Length);
                _sourceFrame += copyFrames;
                return exact;
            }

            byte[] output = new byte[frames * BytesPerFrame];
            int lastSourceIndex = _sourceFrameCount - 1;
            for (int i = 0; i < frames; i++)
            {
                double pos = _sourceFrame + i * PlaybackRate;
                int index0 = Math.Min((int)pos, lastSourceIndex);
                int index1 = Math.Min(index0 + 1, lastSourceIndex);
                double fraction = pos - Math.Floor(pos);
                int offset0 = index0 * BytesPerFrame;
                int offset1 = index1 * BytesPerFrame;
                int outputOffset = i * BytesPerFrame;
                for (int channel = 0; channel < 2; channel++)
                {
                    int byteOffset = channel * 2;
                    short sample0 = ReadSample(_pcm, offset0 + byteOffset);
                    short sample1 = ReadSample(_pcm, offset1 + byteOffset);
                    int interpolated = (int)Math.Round(sample0 + (sample1 - sample0) * fraction);
                    if (interpolated > short.MaxValue) interpolated = short.MaxValue;
                    if (interpolated < short.MinValue) interpolated = short.MinValue;
                    output[outputOffset + byteOffset] = (byte)(interpolated & 0xFF);
                    output[outputOffset + byteOffset + 1] = (byte)((interpolated >> 8) & 0xFF);
                }
            }

            _sourceFrame += frames * PlaybackRate;
            if (_sourceFrame > _sourceFrameCount) _sourceFrame = _sourceFrameCount;
            return output;
        }

        private static short ReadSample(byte[] pcm, int offset)
            => (short)(pcm[offset] | (pcm[offset + 1] << 8));
    }
}
