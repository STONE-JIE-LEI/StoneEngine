using System;

namespace StoneEngine.Video
{
    /// <summary>
    /// 视频解码器的可替换契约：<see cref="VideoPlayer"/> 只依赖本接口与 <see cref="VideoClip"/>，
    /// 具体实现（当前为 FFmpeg）负责解封装、解码、像素格式转换与时间戳归一化。
    /// <para>
    /// 解码器不是线程安全的；播放器在引擎主线程驱动它。返回的 <see cref="VideoFrame"/> 复用解码器
    /// 内部缓冲，仅在一次解码调用内有效。
    /// </para>
    /// </summary>
    public interface IVideoDecoder : IDisposable
    {
        /// <summary>媒体元数据。</summary>
        VideoInfo Info { get; }

        /// <summary>是否已释放。</summary>
        bool IsDisposed { get; }

        /// <summary>
        /// 顺序读取下一帧。首次调用返回首帧；到达文件尾后返回 false 且不再产生新帧。
        /// </summary>
        /// <param name="frame">解码出的帧（缓冲由解码器复用）。</param>
        /// <returns>读到帧返回 true；已到结尾返回 false。</returns>
        bool TryReadNextFrame(out VideoFrame frame);

        /// <summary>
        /// 查看“下一帧”的时间戳而不推进当前帧。若尚未预读，会解码到内部预读缓冲；
        /// 到结尾返回 false。
        /// </summary>
        /// <param name="timestamp">下一帧在剪辑时间轴上的时间。</param>
        /// <returns>存在下一帧返回 true；到结尾返回 false。</returns>
        bool TryPeekNextFrameTimestamp(out TimeSpan timestamp);

        /// <summary>
        /// 定位到 <paramref name="position"/>，返回该时刻应显示的关键帧/中间帧（时间戳不大于
        /// position 的最后一帧；若 position 早于首帧则返回首帧）。定位成功后，下一次
        /// <see cref="TryReadNextFrame"/> 返回其后一帧。
        /// </summary>
        /// <param name="position">目标时间（小于 0 按 0，大于片长按片长处理见实现说明）。</param>
        /// <param name="frame">目标时刻当前帧。</param>
        /// <returns>定位并解码出至少一帧返回 true；无可用画面返回 false。</returns>
        bool Seek(TimeSpan position, out VideoFrame frame);
    }
}
