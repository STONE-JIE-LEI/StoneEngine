using System;
using System.IO;
using StoneEngine.Core;

namespace StoneEngine.Video
{
    /// <summary>
    /// 已探测的视频剪辑资产：保存元数据与来源（本地文件路径，或供内存/内嵌资源使用的字节）。
    /// 多个 <see cref="VideoPlayer"/> 可共享同一份 <see cref="VideoClip"/>，各自通过
    /// <see cref="CreateDecoder"/> 创建独立解码器与播放进度。剪辑本身不持有 GPU 资源。
    /// </summary>
    public sealed class VideoClip : IDisposable
    {
        private string? _sourcePath;
        private byte[]? _data;
        private readonly object _audioGate = new();
        private bool _audioDecoded;
        private byte[]? _audioPcm;

        /// <summary>资产名（ResourceManager 注册名或文件名去扩展名）。</summary>
        public string Name { get; }

        /// <summary>打开时探测的媒体元数据。</summary>
        public VideoInfo Info { get; }

        /// <summary>本地来源路径；内存加载时为 null。</summary>
        public string? SourcePath => _sourcePath;

        /// <summary>是否已释放。</summary>
        public bool IsDisposed { get; private set; }

        private VideoClip(string name, string? sourcePath, byte[]? data, VideoInfo info)
        {
            Name = name;
            _sourcePath = sourcePath;
            _data = data;
            Info = info;
        }

        /// <summary>
        /// 打开本地视频文件并探测元数据。任何 FFmpeg 支持的容器/编码（MP4/MOV/MKV/WebM/AVI/WMV/FLV/MPEG-TS 等）均可。
        /// </summary>
        /// <param name="path">视频文件路径。</param>
        /// <param name="name">可选资产名（默认文件名去扩展名）。</param>
        public static VideoClip Open(string path, string? name = null)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("视频路径不能为空。", nameof(path));
            string full = Path.GetFullPath(path);
            if (!File.Exists(full)) throw new FileNotFoundException("视频文件不存在。", full);

            // 通过一次真实解码器打开来做探测，保证“能打开 = 有可用视频轨 + 解码器可用”。
            using var probe = new FFmpegVideoDecoder(full, null);
            return new VideoClip(
                name ?? Path.GetFileNameWithoutExtension(full),
                full,
                null,
                probe.Info);
        }

        /// <summary>
        /// 从内存字节创建剪辑（例如解包到内存的 Content 或 res: 嵌入资源）。
        /// 字节会被复制一次，调用方之后可安全复用/清空原数组。
        /// </summary>
        public static VideoClip FromBytes(byte[] data, string? name = null)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (data.Length == 0) throw new ArgumentException("视频字节不能为空。", nameof(data));
            byte[] owned = new byte[data.Length];
            Buffer.BlockCopy(data, 0, owned, 0, data.Length);
            return FromOwnedBytes(owned, name);
        }

        /// <summary>资源加载器内部入口：接管传入数组的所有权，避免大文件二次复制。</summary>
        internal static VideoClip FromOwnedBytes(byte[] owned, string? name = null)
        {
            using var probe = new FFmpegVideoDecoder(null, owned);
            return new VideoClip(name ?? "memory", null, owned, probe.Info);
        }

        /// <summary>
        /// 为一次播放创建独立的解码会话。调用方负责释放返回的解码器；剪辑本身可在多个玩家间共享。
        /// </summary>
        public IVideoDecoder CreateDecoder()
        {
            ThrowIfDisposed();
            return new FFmpegVideoDecoder(_sourcePath, _data);
        }

        /// <summary>释放剪辑持有的来源引用；已创建的解码器不受影响。</summary>
        public void Dispose()
        {
            if (IsDisposed) return;
            IsDisposed = true;
            _sourcePath = null;
            _data = null;
            lock (_audioGate)
            {
                _audioPcm = null;
                _audioDecoded = true;
            }
        }

        /// <summary>
        /// 解码并缓存音频轨为 48 kHz / 立体声 / 16-bit PCM。无音频轨或解码失败返回 null。
        /// 以剪辑为单位共享，多个播放器共用同一 PCM 缓冲（只读）。
        /// </summary>
        internal byte[]? GetOrDecodeAudioPcm()
        {
            if (IsDisposed || !Info.HasAudio) return null;
            lock (_audioGate)
            {
                if (_audioDecoded) return _audioPcm;
                _audioDecoded = true;
                try
                {
                    _audioPcm = FFmpegAudioDecoder.DecodeAllToPcm(_sourcePath, _data);
                }
                catch (Exception ex)
                {
                    _audioPcm = null;
                    DebugLog.Warn($"[Video] 视频《{Name}》音频轨解码失败，将静音播放视频（{ex.GetType().Name}: {ex.Message}）");
                }
                return _audioPcm;
            }
        }

        private void ThrowIfDisposed()
        {
            if (IsDisposed) throw new ObjectDisposedException(nameof(VideoClip));
        }
    }
}
