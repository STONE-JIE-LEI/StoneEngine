using System;
using System.IO;
using System.Runtime.InteropServices;
using FFmpeg.AutoGen;

namespace StoneEngine.Video
{
    /// <summary>
    /// 基于 FFmpeg libavformat/libavcodec/libswscale 的软件视频解码器。
    /// <para>
    /// 仅解码最佳视频轨并转换为 RGBA8888；音频轨不在此解码。关键帧定位采用“回退关键帧 + 顺序解码到目标帧”，
    /// 因此任意 Seek 都能得到目标时刻应显示的那一帧，而不是仅最近关键帧。
    /// </para>
    /// </summary>
    public sealed unsafe class FFmpegVideoDecoder : IVideoDecoder
    {
        private const int SeekFlagBackward = 1;   // AVSEEK_FLAG_BACKWARD
        private const int SwsBilinear = 2;        // SWS_BILINEAR
        private const long NoPts = long.MinValue; // AV_NOPTS_VALUE
        private const int AverrorEof = -541478725; // AVERROR_EOF
        private const int AverrorEagain = -11;    // EAGAIN
        private const double TimeBase = 1_000_000.0;

        private AVFormatContext* _format;
        private AVCodecContext* _codec;
        private AVStream* _stream;
        private AVPacket* _packet;
        private AVFrame* _frame;
        private SwsContext* _sws;

        private int _streamIndex;
        private int _width;
        private int _height;
        private ulong _timeBaseDenominator;
        private double _timeBaseSeconds;
        private long _startTimeTicks;
        private double _frameDurationSeconds;
        private double _syntheticTimestampSeconds;
        private double _lastDecodedSeconds;
        private bool _hasDecodedAny;
        private bool _disposed;

        // 两块可复用的 RGBA 输出缓冲，供“当前帧 / 预读帧”乒乓使用。
        private readonly byte[][] _buffers = new byte[2][];
        private int _activeIndex = -1;
        private double _activeTimestampSeconds;
        private double _activeDurationSeconds;
        private bool _lookaheadValid;
        private bool _lookaheadEof;
        private int _lookaheadIndex;
        private double _lookaheadTimestampSeconds;
        private double _lookaheadDurationSeconds;

        private bool _demuxEof;
        private bool _flushPacketSent;
        private string? _tempPath;
        private string? _sourcePath;

        /// <inheritdoc/>
        public VideoInfo Info { get; }

        /// <inheritdoc/>
        public bool IsDisposed => _disposed;

        /// <summary>
        /// 从本地文件打开；或传入内存字节（会落到私有临时文件，释放时删除）。
        /// </summary>
        internal FFmpegVideoDecoder(string? sourcePath, byte[]? data)
        {
            FFmpegNative.EnsureInitialized();
            string openPath;
            if (!string.IsNullOrEmpty(sourcePath))
            {
                openPath = sourcePath!;
            }
            else if (data != null && data.Length > 0)
            {
                openPath = WriteTemporarySource(data);
            }
            else
            {
                throw new ArgumentException("必须提供视频路径或字节数据。");
            }
            _sourcePath = openPath;

            try
            {
                Open(openPath);
                _buffers[0] = new byte[checked(_width * _height * 4)];
                _buffers[1] = new byte[checked(_width * _height * 4)];

                bool hasAudio = false;
                long bitRate = _format->bit_rate;
                for (uint i = 0; i < _format->nb_streams; i++)
                {
                    AVCodecParameters* par = _format->streams[i]->codecpar;
                    if (par != null && par->codec_type == AVMediaType.AVMEDIA_TYPE_AUDIO)
                        hasAudio = true;
                }

                Info = new VideoInfo(
                    _width,
                    _height,
                    TimeSpan.FromSeconds(ReadDurationSeconds()),
                    ReadFrameRate(),
                    ReadCodecName(),
                    ReadFormatName(),
                    bitRate,
                    hasAudio);
            }
            catch
            {
                DisposeNative();
                throw;
            }
        }

        private string WriteTemporarySource(byte[] data)
        {
            string dir = Path.Combine(Path.GetTempPath(), "StoneEngine.Video");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".video");
            File.WriteAllBytes(path, data);
            _tempPath = path;
            return path;
        }

        private void Open(string path)
        {
            AVFormatContext* format = null;
            int ret = ffmpeg.avformat_open_input(&format, path, null, null);
            if (ret < 0) throw Error("无法打开视频文件", ret);
            _format = format;

            ret = ffmpeg.avformat_find_stream_info(_format, null);
            if (ret < 0) throw Error("无法读取视频流信息", ret);

            AVCodec* decoder = null;
            int streamIndex = ffmpeg.av_find_best_stream(
                _format, AVMediaType.AVMEDIA_TYPE_VIDEO, -1, -1, &decoder, 0);
            if (streamIndex < 0 || decoder == null)
                throw Error("未找到可解码的视频流", streamIndex);
            _streamIndex = streamIndex;
            _stream = _format->streams[streamIndex];

            _codec = ffmpeg.avcodec_alloc_context3(decoder);
            if (_codec == null) throw new InvalidOperationException("FFmpeg 无法分配解码器上下文。");
            ret = ffmpeg.avcodec_parameters_to_context(_codec, _stream->codecpar);
            if (ret < 0) throw Error("无法复制视频流参数", ret);
            ret = ffmpeg.avcodec_open2(_codec, decoder, null);
            if (ret < 0) throw Error("无法打开视频解码器", ret);

            _width = _codec->width;
            _height = _codec->height;
            if (_width <= 0 || _height <= 0)
                throw new InvalidOperationException("视频流尺寸无效。");

            AVRational timeBase = _stream->time_base;
            _timeBaseSeconds = timeBase.den > 0 ? (double)timeBase.num / timeBase.den : 0.0;
            if (_timeBaseSeconds <= 0.0 || double.IsNaN(_timeBaseSeconds) || double.IsInfinity(_timeBaseSeconds))
                _timeBaseSeconds = 1.0 / 1000.0;

            long start = _stream->start_time;
            if (start == NoPts) start = _format->start_time != NoPts ? _format->start_time : 0;
            _startTimeTicks = start;
            _frameDurationSeconds = ComputeFrameDurationSeconds();
            _syntheticTimestampSeconds = 0.0;
            _lastDecodedSeconds = 0.0;

            _frame = ffmpeg.av_frame_alloc();
            _packet = ffmpeg.av_packet_alloc();
            if (_frame == null || _packet == null)
                throw new InvalidOperationException("FFmpeg 无法分配帧/包缓冲。");

            _sws = ffmpeg.sws_getContext(
                _width, _height, (AVPixelFormat)_codec->pix_fmt,
                _width, _height, AVPixelFormat.AV_PIX_FMT_RGBA,
                SwsBilinear, null, null, null);
            if (_sws == null)
                throw new InvalidOperationException("FFmpeg 无法创建 RGBA 像素格式转换器。");
        }

        private double ReadFrameRate()
        {
            double avg = ffmpeg.av_q2d(_stream->avg_frame_rate);
            if (avg > 0.001 && avg < 1000.0) return avg;
            double real = ffmpeg.av_q2d(_stream->r_frame_rate);
            if (real > 0.001 && real < 1000.0) return real;
            return 0.0;
        }

        private double ComputeFrameDurationSeconds()
        {
            double rate = ReadFrameRate();
            return rate > 0.001 ? 1.0 / rate : 1.0 / 30.0;
        }

        private double ReadDurationSeconds()
        {
            double duration = 0.0;
            if (_format->duration != NoPts && _format->duration > 0)
                duration = _format->duration / TimeBase;
            else if (_stream->duration != NoPts && _stream->duration > 0)
                duration = _stream->duration * _timeBaseSeconds;
            else if (_stream->nb_frames > 0)
                duration = _stream->nb_frames * _frameDurationSeconds;
            return double.IsFinite(duration) && duration > 0.0 ? duration : 0.0;
        }

        private string ReadCodecName()
        {
            try
            {
                byte* name = _codec->codec != null ? _codec->codec->name : null;
                return name != null ? (Marshal.PtrToStringUTF8((IntPtr)name) ?? "unknown") : "unknown";
            }
            catch
            {
                return "unknown";
            }
        }

        private string ReadFormatName()
        {
            try
            {
                byte* name = _format->iformat != null ? _format->iformat->name : null;
                return name != null ? (Marshal.PtrToStringUTF8((IntPtr)name) ?? "unknown") : "unknown";
            }
            catch
            {
                return "unknown";
            }
        }

        /// <inheritdoc/>
        public bool TryReadNextFrame(out VideoFrame frame)
        {
            ThrowIfDisposed();
            if (!EnsureLookahead())
            {
                frame = default;
                return false;
            }

            int index = _lookaheadIndex;
            _activeIndex = index;
            _activeTimestampSeconds = _lookaheadTimestampSeconds;
            _activeDurationSeconds = _lookaheadDurationSeconds;
            _lookaheadValid = false;
            frame = MakeFrame(index, _lookaheadTimestampSeconds, _lookaheadDurationSeconds);
            return true;
        }

        /// <inheritdoc/>
        public bool TryPeekNextFrameTimestamp(out TimeSpan timestamp)
        {
            ThrowIfDisposed();
            if (!EnsureLookahead())
            {
                timestamp = default;
                return false;
            }
            timestamp = TimeSpan.FromSeconds(_lookaheadTimestampSeconds);
            return true;
        }

        /// <summary>确保“下一帧”已经解码到与当前帧不同的另一块缓冲中。</summary>
        private bool EnsureLookahead()
        {
            if (_lookaheadValid) return true;
            if (_lookaheadEof) return false;

            int index = _activeIndex == 0 ? 1 : 0;
            if (DecodeIntoBuffer(index, out double ts, out double dur))
            {
                _lookaheadIndex = index;
                _lookaheadTimestampSeconds = ts;
                _lookaheadDurationSeconds = dur;
                _lookaheadValid = true;
                return true;
            }

            _lookaheadEof = true;
            return false;
        }

        /// <inheritdoc/>
        public bool Seek(TimeSpan position, out VideoFrame frame)
        {
            ThrowIfDisposed();
            double target = position.TotalSeconds;
            if (double.IsNaN(target) || target < 0.0) target = 0.0;
            double duration = Info.Duration.TotalSeconds;
            if (duration > 0.0 && target > duration) target = duration;

            // 第一次：按关键帧回退 seek + 顺序解码到目标。
            bool landedAfterTarget;
            if (TryDecodeAtTarget(target, useSeek: true, out frame, out landedAfterTarget)) return true;

            // 第二次：seek 失败，或定位错误地落在目标之后（某些 MPEG-TS 等容器会出现）。
            // 从头重新打开，顺序解码到目标，保证任意 Seek 的语义正确。
            try
            {
                ReopenSource();
            }
            catch
            {
                frame = default;
                return false;
            }

            bool _;
            return TryDecodeAtTarget(target, useSeek: false, out frame, out _);
        }

        /// <summary>
        /// 在已定位到目标附近（或刚从头打开）的解码状态上顺序解码，选出目标时刻应显示的帧。
        /// <paramref name="useSeek"/>=true 时先做关键帧回退 seek；若首帧晚于目标则返回 false 并置
        /// <paramref name="landedAfterTarget"/>，由调用方从头重解。
        /// </summary>
        private bool TryDecodeAtTarget(double target, bool useSeek, out VideoFrame frame, out bool landedAfterTarget)
        {
            frame = default;
            landedAfterTarget = false;

            if (useSeek)
            {
                long targetTicks = _startTimeTicks + (long)Math.Round(target / _timeBaseSeconds);
                int ret = ffmpeg.av_seek_frame(_format, _streamIndex, targetTicks, SeekFlagBackward);
                if (ret < 0)
                {
                    // 有些容器/解复用器对按流索引的 seek 支持不佳，这里直接交给从头顺序解码兜底。
                    _ = ret;
                    return false;
                }
                ffmpeg.avcodec_flush_buffers(_codec);
            }

            ResetDecodeState();

            // 从回退到的关键帧开始顺序解码：保留时间戳 <= target 的最后一帧作为当前帧，
            // 第一个 > target 的帧留在另一缓冲里当作 lookahead。
            bool hasCandidate = false;
            const double epsilon = 0.0005;
            while (true)
            {
                int bufferIndex = _activeIndex == 0 ? 1 : 0;
                if (!DecodeIntoBuffer(bufferIndex, out double ts, out double dur))
                {
                    _lookaheadEof = true;
                    _lookaheadValid = false;
                    break;
                }

                if (ts <= target + epsilon)
                {
                    _activeIndex = bufferIndex;
                    _activeTimestampSeconds = ts;
                    _activeDurationSeconds = dur;
                    hasCandidate = true;
                    continue;
                }

                if (!hasCandidate)
                {
                    if (useSeek)
                    {
                        // seek 落点比目标还晚（不能只靠当前帧冒充目标帧）：交给调用方从头顺序解码。
                        landedAfterTarget = true;
                        return false;
                    }

                    // 从头打开时目标早于首帧（首帧时间被钳到 0 的边界情况）：首帧即当前帧。
                    _activeIndex = bufferIndex;
                    _activeTimestampSeconds = ts;
                    _activeDurationSeconds = dur;
                    hasCandidate = true;
                    continue;
                }

                // 这是目标时刻之后的第一帧：保留为下一帧，不覆盖当前候选帧。
                _lookaheadIndex = bufferIndex;
                _lookaheadTimestampSeconds = ts;
                _lookaheadDurationSeconds = dur;
                _lookaheadValid = true;
                _lookaheadEof = false;
                break;
            }

            if (!hasCandidate)
            {
                // 没有解码出任何帧（损坏流/空流）。
                return false;
            }

            frame = MakeFrame(_activeIndex, _activeTimestampSeconds, _activeDurationSeconds);
            return true;
        }

        private void ResetDecodeState()
        {
            _activeIndex = -1;
            _activeTimestampSeconds = 0.0;
            _activeDurationSeconds = _frameDurationSeconds;
            _lookaheadValid = false;
            _lookaheadEof = false;
            _demuxEof = false;
            _flushPacketSent = false;
            _syntheticTimestampSeconds = 0.0;
            _hasDecodedAny = false;
            _lastDecodedSeconds = 0.0;
        }

        /// <summary>关闭并从来源路径重新打开全部解复用/解码句柄（Seek 兜底用）；保留临时文件直到最终 Dispose。</summary>
        private void ReopenSource()
        {
            if (string.IsNullOrEmpty(_sourcePath))
                throw new InvalidOperationException("无法从头重开：来源路径未知。");
            ReleaseNativeHandles(deleteTemporarySource: false);
            Open(_sourcePath!);
        }

        private VideoFrame MakeFrame(int bufferIndex, double timestampSeconds, double durationSeconds)
        {
            double ts = timestampSeconds;
            if (double.IsNaN(ts) || ts < 0.0) ts = 0.0;
            double dur = durationSeconds > 0.0 ? durationSeconds : _frameDurationSeconds;
            return new VideoFrame(
                TimeSpan.FromSeconds(ts),
                TimeSpan.FromSeconds(dur),
                _width,
                _height,
                _buffers[bufferIndex]);
        }

        /// <summary>真正驱动 libavcodec 解码一帧并转换到指定缓冲。</summary>
        private bool DecodeIntoBuffer(int bufferIndex, out double timestampSeconds, out double durationSeconds)
        {
            timestampSeconds = 0.0;
            durationSeconds = _frameDurationSeconds;

            while (true)
            {
                int ret = ffmpeg.avcodec_receive_frame(_codec, _frame);
                if (ret == 0)
                {
                    ConvertFrame(_frame, _buffers[bufferIndex]);
                    double ts = NormalizeFrameTimestamp();
                    timestampSeconds = ts;
                    durationSeconds = ReadFrameDuration();
                    return true;
                }
                if (ret == AverrorEof)
                {
                    return false;
                }
                if (ret != AverrorEagain)
                    throw Error("视频解码失败", ret);

                if (_flushPacketSent)
                {
                    // 冲刷包已发送且没有可再输出的帧。
                    return false;
                }

                // 需要喂入下一包（或送入空包开始冲刷解码器）。
                while (true)
                {
                    int read = ffmpeg.av_read_frame(_format, _packet);
                    if (read == AverrorEof)
                    {
                        _demuxEof = true;
                        ffmpeg.avcodec_send_packet(_codec, null);
                        _flushPacketSent = true;
                        break;
                    }
                    if (read < 0) throw Error("读取视频包失败", read);

                    if (_packet->stream_index != _streamIndex)
                    {
                        ffmpeg.av_packet_unref(_packet);
                        continue;
                    }

                    int send = ffmpeg.avcodec_send_packet(_codec, _packet);
                    ffmpeg.av_packet_unref(_packet);
                    if (send < 0 && send != AverrorEagain && send != AverrorEof)
                        throw Error("送入视频包失败", send);
                    break;
                }
            }
        }

        private void ConvertFrame(AVFrame* frame, byte[] destination)
        {
            if (frame->width != _width || frame->height != _height)
                throw new InvalidOperationException(
                    $"视频帧尺寸在播放中发生变化（{frame->width}x{frame->height} → 需要重新打开）。");

            byte*[] sourceData = new byte*[8];
            int[] sourceLines = new int[8];
            for (uint i = 0; i < 8; i++)
            {
                sourceData[i] = frame->data[i];
                sourceLines[i] = frame->linesize[i];
            }

            fixed (byte* destinationPtr = destination)
            {
                byte*[] destinationData = { destinationPtr, null, null, null, null, null, null, null };
                int[] destinationLines = { _width * 4, 0, 0, 0, 0, 0, 0, 0 };
                int rows = ffmpeg.sws_scale(
                    _sws, sourceData, sourceLines, 0, _height,
                    destinationData, destinationLines);
                if (rows != _height)
                    throw new InvalidOperationException($"FFmpeg 像素格式转换不完整（{rows}/{_height} 行）。");
            }
        }

        private double NormalizeFrameTimestamp()
        {
            long pts = _frame->best_effort_timestamp;
            if (pts == NoPts) pts = _frame->pts;

            double seconds;
            if (pts == NoPts)
            {
                seconds = _syntheticTimestampSeconds;
            }
            else
            {
                seconds = (pts - _startTimeTicks) * _timeBaseSeconds;
            }

            if (!double.IsFinite(seconds) || seconds < 0.0) seconds = 0.0;
            // 某些损坏/编辑过的文件时间戳倒退：保证解码器输出单调不减，播放器不会来回跳帧。
            if (_hasDecodedAny && seconds < _lastDecodedSeconds) seconds = _lastDecodedSeconds;

            _lastDecodedSeconds = seconds;
            _hasDecodedAny = true;
            _syntheticTimestampSeconds = seconds + _frameDurationSeconds;
            return seconds;
        }

        private double ReadFrameDuration()
        {
            long raw = _frame->duration;
            double seconds = raw > 0 ? raw * _timeBaseSeconds : _frameDurationSeconds;
            if (!double.IsFinite(seconds) || seconds <= 0.0) seconds = _frameDurationSeconds;
            return seconds;
        }

        private InvalidOperationException Error(string action, int code)
        {
            return new InvalidOperationException($"{action}（FFmpeg {code}：{ErrorText(code)}）。");
        }

        private static string ErrorText(int code)
        {
            byte* buffer = stackalloc byte[512];
            try
            {
                if (ffmpeg.av_strerror(code, buffer, 512) == 0)
                    return Marshal.PtrToStringUTF8((IntPtr)buffer) ?? "error " + code;
            }
            catch
            {
                // 忽略错误文本查询失败。
            }
            return "error " + code;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(FFmpegVideoDecoder));
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            DisposeNative();
            GC.SuppressFinalize(this);
        }

        /// <summary>忘记释放时的兜底：回收原生格式/解码上下文与临时来源文件。</summary>
        ~FFmpegVideoDecoder()
        {
            if (_disposed) return;
            _disposed = true;
            try { DisposeNative(); } catch { /* 进程退出/原生库已卸载 */ }
        }

        private void DisposeNative()
        {
            ReleaseNativeHandles(deleteTemporarySource: true);
        }

        private void ReleaseNativeHandles(bool deleteTemporarySource)
        {
            if (_sws != null)
            {
                ffmpeg.sws_freeContext(_sws);
                _sws = null;
            }
            if (_frame != null)
            {
                AVFrame* frame = _frame;
                ffmpeg.av_frame_free(&frame);
                _frame = null;
            }
            if (_packet != null)
            {
                AVPacket* packet = _packet;
                ffmpeg.av_packet_free(&packet);
                _packet = null;
            }
            if (_codec != null)
            {
                AVCodecContext* codec = _codec;
                ffmpeg.avcodec_free_context(&codec);
                _codec = null;
            }
            if (_format != null)
            {
                AVFormatContext* format = _format;
                ffmpeg.avformat_close_input(&format);
                _format = null;
            }
            _stream = null;
            _activeIndex = -1;
            _lookaheadValid = false;
            _lookaheadEof = false;

            if (deleteTemporarySource && _tempPath != null)
            {
                try { File.Delete(_tempPath); } catch { }
                _tempPath = null;
            }
        }
    }
}
