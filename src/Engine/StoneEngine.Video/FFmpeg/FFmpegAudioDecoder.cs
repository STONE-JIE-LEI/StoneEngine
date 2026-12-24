using System;
using System.IO;
using System.Runtime.InteropServices;
using FFmpeg.AutoGen;

namespace StoneEngine.Video
{
    /// <summary>
    /// 从视频容器中解码最佳音频轨，并统一转换为 48 kHz / 立体声 / 16-bit PCM（S16LE interleaved）。
    /// 结果由 <see cref="VideoClip"/> 缓存并在多个播放器间共享；供 <see cref="VideoPlayer"/> 的
    /// <c>DynamicSoundEffectInstance</c> 输出使用。无音频轨时返回 null。
    /// </summary>
    internal static unsafe class FFmpegAudioDecoder
    {
        internal const int OutputSampleRate = 48000;
        internal const int OutputChannels = 2;
        internal const int BytesPerSample = 2;
        internal const int BytesPerFrame = OutputChannels * BytesPerSample;

        private const int AverrorEof = -541478725;
        private const int AverrorEagain = -11;

        public static byte[]? DecodeAllToPcm(string? sourcePath, byte[]? data)
        {
            FFmpegNative.EnsureInitialized();

            string? tempPath = null;
            AVFormatContext* format = null;
            AVCodecContext* codec = null;
            AVPacket* packet = null;
            AVFrame* frame = null;
            SwrContext* swr = null;

            try
            {
                string openPath;
                if (!string.IsNullOrEmpty(sourcePath))
                {
                    openPath = sourcePath!;
                }
                else if (data != null && data.Length > 0)
                {
                    string dir = Path.Combine(Path.GetTempPath(), "StoneEngine.Video");
                    Directory.CreateDirectory(dir);
                    tempPath = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".audio");
                    File.WriteAllBytes(tempPath, data);
                    openPath = tempPath;
                }
                else
                {
                    return null;
                }

                AVFormatContext* fmt = null;
                int ret = ffmpeg.avformat_open_input(&fmt, openPath, null, null);
                if (ret < 0) throw Error("无法打开视频容器（音频）", ret);
                format = fmt;
                ret = ffmpeg.avformat_find_stream_info(format, null);
                if (ret < 0) throw Error("无法读取音频流信息", ret);

                AVCodec* decoder = null;
                int streamIndex = ffmpeg.av_find_best_stream(
                    format, AVMediaType.AVMEDIA_TYPE_AUDIO, -1, -1, &decoder, 0);
                if (streamIndex < 0 || decoder == null) return null; // 容器没有音频轨

                AVStream* stream = format->streams[streamIndex];
                codec = ffmpeg.avcodec_alloc_context3(decoder);
                if (codec == null) throw new InvalidOperationException("FFmpeg 无法分配音频解码器上下文。");
                ret = ffmpeg.avcodec_parameters_to_context(codec, stream->codecpar);
                if (ret < 0) throw Error("无法复制音频流参数", ret);
                ret = ffmpeg.avcodec_open2(codec, decoder, null);
                if (ret < 0) throw Error("无法打开音频解码器", ret);

                packet = ffmpeg.av_packet_alloc();
                frame = ffmpeg.av_frame_alloc();
                if (packet == null || frame == null)
                    throw new InvalidOperationException("FFmpeg 无法分配音频帧/包缓冲。");

                AVChannelLayout outLayout;
                ffmpeg.av_channel_layout_default(&outLayout, OutputChannels);

                using var pcm = new MemoryStream();
                bool swrReady = false;
                bool flushSent = false;

                while (true)
                {
                    ret = ffmpeg.avcodec_receive_frame(codec, frame);
                    if (ret == 0)
                    {
                        if (!swrReady)
                        {
                            AVChannelLayout inLayout = frame->ch_layout;
                            if (inLayout.nb_channels <= 0) inLayout = codec->ch_layout;
                            if (inLayout.nb_channels <= 0)
                                ffmpeg.av_channel_layout_default(&inLayout, OutputChannels);
                            int inSampleRate = frame->sample_rate > 0 ? frame->sample_rate : codec->sample_rate;
                            if (inSampleRate <= 0) inSampleRate = OutputSampleRate;

                            SwrContext* newSwr = null;
                            ret = ffmpeg.swr_alloc_set_opts2(
                                &newSwr,
                                &outLayout, AVSampleFormat.AV_SAMPLE_FMT_S16, OutputSampleRate,
                                &inLayout, (AVSampleFormat)frame->format, inSampleRate,
                                0, null);
                            if (ret < 0) throw Error("无法创建音频重采样上下文", ret);
                            swr = newSwr;
                            ret = ffmpeg.swr_init(swr);
                            if (ret < 0) throw Error("无法初始化音频重采样器", ret);
                            swrReady = true;
                        }

                        int maxOut = (int)ffmpeg.swr_get_out_samples(swr, frame->nb_samples);
                        if (maxOut < 0) maxOut = frame->nb_samples * 2 + 256;
                        if (maxOut > 0)
                        {
                            byte[] convertedBytes = new byte[checked(maxOut * BytesPerFrame)];
                            fixed (byte* outPtr = convertedBytes)
                            {
                                byte** outData = stackalloc byte*[1];
                                outData[0] = outPtr;
                                int converted = ffmpeg.swr_convert(
                                    swr, outData, maxOut, frame->extended_data, frame->nb_samples);
                                if (converted < 0) throw Error("音频重采样失败", converted);
                                pcm.Write(convertedBytes, 0, converted * BytesPerFrame);
                            }
                        }
                        ffmpeg.av_frame_unref(frame);
                        continue;
                    }

                    if (ret == AverrorEof) break;
                    if (ret != AverrorEagain) throw Error("音频解码失败", ret);
                    if (flushSent) break;

                    while (true)
                    {
                        int read = ffmpeg.av_read_frame(format, packet);
                        if (read == AverrorEof)
                        {
                            ffmpeg.avcodec_send_packet(codec, null);
                            flushSent = true;
                            break;
                        }
                        if (read < 0) throw Error("读取音频包失败", read);
                        if (packet->stream_index != streamIndex)
                        {
                            ffmpeg.av_packet_unref(packet);
                            continue;
                        }
                        int send = ffmpeg.avcodec_send_packet(codec, packet);
                        ffmpeg.av_packet_unref(packet);
                        if (send < 0 && send != AverrorEagain && send != AverrorEof)
                            throw Error("送入音频包失败", send);
                        break;
                    }
                }

                // 冲刷重采样器内部尚未输出的样本（尤其是有重采样比例时）。
                if (swrReady)
                {
                    const int flushCapacity = 8192;
                    byte[] flushBuffer = new byte[flushCapacity * BytesPerFrame];
                    fixed (byte* outPtr = flushBuffer)
                    {
                        byte** outData = stackalloc byte*[1];
                        outData[0] = outPtr;
                        while (true)
                        {
                            int converted = ffmpeg.swr_convert(swr, outData, flushCapacity, null, 0);
                            if (converted <= 0) break;
                            pcm.Write(flushBuffer, 0, converted * BytesPerFrame);
                        }
                    }
                }

                return pcm.Length > 0 ? pcm.ToArray() : null;
            }
            finally
            {
                if (swr != null)
                {
                    SwrContext* s = swr;
                    ffmpeg.swr_free(&s);
                }
                if (frame != null)
                {
                    AVFrame* f = frame;
                    ffmpeg.av_frame_free(&f);
                }
                if (packet != null)
                {
                    AVPacket* p = packet;
                    ffmpeg.av_packet_free(&p);
                }
                if (codec != null)
                {
                    AVCodecContext* c = codec;
                    ffmpeg.avcodec_free_context(&c);
                }
                if (format != null)
                {
                    AVFormatContext* f = format;
                    ffmpeg.avformat_close_input(&f);
                }
                if (tempPath != null)
                {
                    try { File.Delete(tempPath); } catch { }
                }
            }
        }

        private static InvalidOperationException Error(string action, int code)
        {
            byte* buffer = stackalloc byte[512];
            string text = "error " + code;
            try
            {
                if (ffmpeg.av_strerror(code, buffer, 512) == 0)
                    text = Marshal.PtrToStringUTF8((IntPtr)buffer) ?? text;
            }
            catch { }
            return new InvalidOperationException($"{action}（FFmpeg {code}：{text}）。");
        }
    }
}
