using System;

namespace StoneEngine.Video
{
    /// <summary>
    /// 一帧已解码的视频画面：紧凑 RGBA8888（每像素 4 字节，行间无 padding）。
    /// <para>
    /// <see cref="Pixels"/> 由解码器内部的帧缓冲支撑；为减少逐帧分配，其内容会在下一次
    /// <c>TryReadNextFrame</c>/<c>Seek</c>/<c>Dispose</c> 后失效。需要跨帧保留时请自行复制。
    /// </para>
    /// </summary>
    public readonly struct VideoFrame
    {
        /// <summary>该帧在剪辑时间轴上的起始时间（首帧归零，已扣除容器起始偏移）。</summary>
        public TimeSpan Timestamp { get; }

        /// <summary>预计显示时长（用于最后一帧停留与帧率估算，不保证逐帧精确）。</summary>
        public TimeSpan Duration { get; }

        /// <summary>帧宽（像素）。</summary>
        public int Width { get; }

        /// <summary>帧高（像素）。</summary>
        public int Height { get; }

        /// <summary>源帧率（仅用于显示时长元数据；<see cref="Pixels"/> 始终是 RGBA8，每像素 4 字节）。</summary>
        public int Stride => checked(Width * 4);

        /// <summary>RGBA8888 像素数据（长度 = Width × Height × 4），由解码器复用其底层缓冲区。</summary>
        public ReadOnlyMemory<byte> Pixels { get; }

        /// <summary>创建帧描述。</summary>
        public VideoFrame(TimeSpan timestamp, TimeSpan duration, int width, int height, ReadOnlyMemory<byte> pixels)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
            if (pixels.Length < checked(width * height * 4))
                throw new ArgumentException("RGBA8888 像素缓冲区长度不足。", nameof(pixels));
            Timestamp = timestamp;
            Duration = duration;
            Width = width;
            Height = height;
            Pixels = pixels;
        }
    }
}
